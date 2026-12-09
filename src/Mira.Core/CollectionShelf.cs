using System.Text.Json;
using System.Text.Json.Nodes;

namespace Mira.Core;

/// <summary>
/// « L'étagère » (ogsas, maquette A, 2026-11-16, /mnt/project-files/collections-maquettes/): a Jellyfin collection grouped
/// in the library, one card for a franchise (Monogatari: 14 shows and 3 movies) in Movies, Shows and Your library, in
/// place of its titles; a click opens its page, its titles numbered in their watch order. Home and the search always show
/// the titles themselves. Nothing is read but Jellyfin: its collections (sagas from TMDb, those made by hand), their
/// titles, and this account's choices (<see cref="Preference"/>).
/// </summary>
public static class CollectionShelf
{
    /// <summary>
    /// Where each collection's choices are kept: a custom preference of Mira's display preferences of the account (beside
    /// « mira.choices »), so they follow the account to its other devices. Jellyfin keeps no order of its own for a
    /// collection's titles (Items?parentId= sorts them, whatever DisplayOrder says: checked on 12.1).
    /// </summary>
    public const string Preference = "mira.collections";
    /// <summary>Titles a collection needs in a page for its card to take their place: one title shows as itself.</summary>
    public const int Least = 2;

    /// <summary>What this account chose for one collection: grouped or not (null: <see cref="Automatic"/>), and its watch order.</summary>
    public sealed record Choice(bool? Grouped = null, IReadOnlyList<string>? Order = null)
    {
        public bool Empty => Grouped is null && (Order is null || Order.Count == 0);
    }

    /// <summary>
    /// A collection Jellyfin made by itself (a saga of TMDb: its ids) is grouped unless this account said no; one made by
    /// hand (« Soirées ») stays a list, its titles in the grids, unless it said yes.
    /// </summary>
    public static bool Automatic(MediaItem box) => box.ProviderIds?.Values.Any(x => !string.IsNullOrWhiteSpace(x)) == true;
    public static bool Grouped(MediaItem box, Choice? choice) => choice?.Grouped ?? Automatic(box);

    /// <summary>The choices kept on Jellyfin (the preference's text); anything unreadable counts as nothing.</summary>
    public static Dictionary<string, Choice> Read(JsonNode? node)
    {
        var read = new Dictionary<string, Choice>(StringComparer.OrdinalIgnoreCase);
        if (node is JsonValue text && text.GetValueKind() == JsonValueKind.String)
            try { node = JsonNode.Parse(text.GetValue<string>()); } catch (JsonException) { return read; }
        if (node is not JsonObject all) return read;
        foreach (var (id, value) in all)
        {
            if (value is not JsonObject entry || id.Length == 0) continue;
            bool? grouped = entry["grouped"] is JsonValue g && g.GetValueKind() is JsonValueKind.True or JsonValueKind.False ? g.GetValue<bool>() : null;
            var order = entry["order"] is JsonArray list ? list.OfType<JsonValue>().Where(x => x.GetValueKind() == JsonValueKind.String).Select(x => x.GetValue<string>()).Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList() : null;
            var choice = new Choice(grouped, order is { Count: > 0 } ? order : null);
            if (!choice.Empty) read[id] = choice;
        }
        return read;
    }
    /// <summary>The preference's text for these choices, an empty one left out.</summary>
    public static string Write(IReadOnlyDictionary<string, Choice> choices)
    {
        var all = new JsonObject();
        foreach (var (id, choice) in choices.OrderBy(x => x.Key, StringComparer.Ordinal))
        {
            if (choice.Empty) continue;
            var entry = new JsonObject();
            if (choice.Grouped is { } grouped) entry["grouped"] = grouped;
            if (choice.Order is { Count: > 0 } order) entry["order"] = new JsonArray(order.Select(x => (JsonNode?)JsonValue.Create(x)).ToArray());
            all[id] = entry;
        }
        return all.ToJsonString();
    }

    /// <summary>A collection grouped in the library: its own item (name, pictures) and its titles, films and series, each once.</summary>
    public sealed record Shelf(MediaItem Box, IReadOnlyList<MediaItem> Titles);

    /// <summary>
    /// A collection's titles once each, those of a collection inside it (TMDb's « Kizumonogatari Collection » put in
    /// « Monogatari ») taken in its place: never a pile in a pile. <paramref name="children"/>: each collection's own
    /// children as Jellyfin lists them.
    /// </summary>
    public static List<MediaItem> Flatten(string boxId, Func<string, IReadOnlyList<MediaItem>?> children)
    {
        var titles = new List<MediaItem>(); var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase); var boxes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Walk(string id, int depth)
        {
            if (!boxes.Add(id) || depth > 3 || children(id) is not { } list) return;
            foreach (var item in list)
                if (item.Type == "BoxSet") Walk(item.Id, depth + 1);
                else if (TitleCollections.Holds(item) && seen.Add(item.Id)) titles.Add(item);
        }
        Walk(boxId, 0);
        return titles;
    }

    /// <summary>The order the titles came out: year, then day, then name (as Jellyfin sorts a saga).</summary>
    public static List<MediaItem> ByRelease(IEnumerable<MediaItem> titles) =>
        titles.OrderBy(x => x.ProductionYear ?? int.MaxValue).ThenBy(x => x.PremiereDate ?? DateTimeOffset.MaxValue).ThenBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    /// <summary>
    /// The watch order: the order chosen (<see cref="Choice.Order"/>) for the titles it names, then those it does not
    /// (added since) in the order they came out. Without one, the order they came out.
    /// </summary>
    public static List<MediaItem> InOrder(IEnumerable<MediaItem> titles, IReadOnlyList<string>? order)
    {
        var released = ByRelease(titles);
        if (order is not { Count: > 0 }) return released;
        var place = order.Select((id, i) => (id, i)).GroupBy(x => x.id, StringComparer.OrdinalIgnoreCase).ToDictionary(x => x.Key, x => x.First().i, StringComparer.OrdinalIgnoreCase);
        return released.Select((item, i) => (item, i)).OrderBy(x => place.TryGetValue(x.item.Id, out var at) ? at : order.Count + x.i).Select(x => x.item).ToList();
    }
    /// <summary>
    /// The collection row of a title's page, a film's or a series': the collection the library groups it under when known
    /// (<paramref name="grouped"/>: no request), else the one Jellyfin names (<paramref name="asked"/>), all its titles in
    /// the watch order this account chose on the collection's page (<see cref="InOrder"/>), the title itself at its place
    /// (point 7, second half, mock-up A « The row in order », 2026-12-02). Null without a collection, or when the title is
    /// its only one.
    /// </summary>
    public static CollectionRow? RowOf(string titleId, Shelf? grouped, Saga? asked, IReadOnlyDictionary<string, Choice>? choices)
    {
        var (box, titles) = grouped is { } shelf ? (shelf.Box, shelf.Titles) : asked is { } saga ? (saga.Box, (IReadOnlyList<MediaItem>)saga.Items) : (null, []);
        if (box is null) return null;
        var all = InOrder(titles, choices?.GetValueOrDefault(box.Id)?.Order);
        var at = all.FindIndex(x => string.Equals(x.Id, titleId, StringComparison.OrdinalIgnoreCase));
        // A title Jellyfin's collection does not list (yet): its row as before, the others only.
        if (at < 0) return all.Count == 0 ? null : new CollectionRow(box, all, -1);
        return all.Count < 2 ? null : new CollectionRow(box, all, at);
    }
    /// <summary>One title moved up or down the list (« Change the order… »): the ids in their new order.</summary>
    public static List<string> Move(IReadOnlyList<MediaItem> titles, int index, int step)
    {
        var ids = titles.Select(x => x.Id).ToList();
        var to = index + step;
        if (index < 0 || index >= ids.Count || to < 0 || to >= ids.Count) return ids;
        (ids[index], ids[to]) = (ids[to], ids[index]);
        return ids;
    }
    /// <summary>
    /// One title taken to the top or the bottom of the list at once (« Move to top », « Move to bottom »): the last of
    /// 17 brought first in one step instead of 16. The others keep their order. The ids in their new order.
    /// </summary>
    public static List<string> MoveTo(IReadOnlyList<MediaItem> titles, int index, bool top)
    {
        var ids = titles.Select(x => x.Id).ToList();
        if (index < 0 || index >= ids.Count) return ids;
        var id = ids[index];
        ids.RemoveAt(index);
        ids.Insert(top ? 0 : ids.Count, id);
        return ids;
    }

    /// <summary>Which collection each title is grouped under: a title in two takes the one with more titles (Monogatari over its film saga).</summary>
    public sealed class Index
    {
        private readonly Dictionary<string, Shelf> _byTitle = new(StringComparer.OrdinalIgnoreCase);
        public IReadOnlyList<Shelf> Shelves { get; }
        public Index(IEnumerable<Shelf> shelves)
        {
            Shelves = shelves.Where(x => x.Titles.Count >= Least).OrderByDescending(x => x.Titles.Count).ThenBy(x => x.Box.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            foreach (var shelf in Shelves) foreach (var title in shelf.Titles) _byTitle.TryAdd(title.Id, shelf);
        }
        public static readonly Index None = new([]);
        public Shelf? Of(string titleId) => _byTitle.GetValueOrDefault(titleId);
        /// <summary>The titles of <paramref name="shelf"/> a page of <paramref name="types"/> holds (films on Movies…) that are grouped under it.</summary>
        public int CountIn(Shelf shelf, string types) => shelf.Titles.Count(x => Holds(types, x) && ReferenceEquals(Of(x.Id), shelf));
        /// <summary>
        /// What the grid shows of this grouping: each collection (its name, its picture), its titles in their order, how
        /// far each is watched. Two groupings alike here draw a page the same way (<see cref="Same"/>).
        /// </summary>
        public string Signature => string.Join('\n', Shelves.Select(x => string.Join('|', [x.Box.Id, x.Box.Name, x.Box.ImageTags.GetValueOrDefault("Primary") ?? "",
            .. x.Titles.Select(t => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{t.Id}:{t.ImageTags.GetValueOrDefault("Primary")}:{Progress(t):0.###}"))])));
    }
    /// <summary>Whether two groupings draw a page the same way (<see cref="Index.Signature"/>): a refresh regroups the page only when they do not.</summary>
    public static bool Same(Index a, Index b) => ReferenceEquals(a, b) || a.Signature == b.Signature;
    /// <summary>The grouping kept in the account's library cache (<see cref="LibraryStore.SaveGrouping"/>): its collections and this account's choices.</summary>
    public sealed record Kept(Index Index, IReadOnlyDictionary<string, Choice> Choices);
    /// <summary>How a refresh of a grouped page (Movies, Shows, Your library) uses the grouping known before it (Windows).</summary>
    public enum Known
    {
        /// <summary>Jellyfin said it moments ago: the page is grouped with it, nothing asked.</summary>
        AsIs,
        /// <summary>Kept from an earlier start, or older than a while: the page is grouped with it at once, Jellyfin asked behind, the page regrouped only when its answer differs.</summary>
        ShowThenAsk,
        /// <summary>Something changed in Mira (a title watched, a collection grouped): Jellyfin's answer is waited for, as the change must show.</summary>
        Wait,
    }
    /// <param name="answered">When Jellyfin last said it in this session; null for a grouping kept from an earlier start.</param>
    /// <param name="forgotten">A change made in Mira since (<see cref="Known.Wait"/>).</param>
    public static Known Freshness(DateTimeOffset? answered, bool forgotten, DateTimeOffset now, TimeSpan age) =>
        forgotten ? Known.Wait : answered is { } at && now - at < age ? Known.AsIs : Known.ShowThenAsk;
    /// <summary>
    /// Whether a grouped collection shows as one card (2026-12-02, point 2 of the library analysis): on a place of the
    /// library (<paramref name="place"/>: Movies, Shows or Your library, a library chosen included, without a search, a
    /// person, a studio or a saga), without Favorites, without a filter (genre, year, watched, picture, audio, subtitles,
    /// rating), and sorted by what does not measure a title (« recent », « title », « year »). Under a filter the card
    /// stood for a whole saga where only some of its titles matched; « rating », « played » and « runtime » ranked it by
    /// one title. Same rule on the iPhone (Shelf.swift), cases « groups » of tests/fixtures/shelf.json.
    /// </summary>
    public static bool Groups(bool place, bool favorites, bool filtered, string sort) =>
        place && !favorites && !filtered && sort is "recent" or "title" or "year";
    private static bool Holds(string types, MediaItem item) => types.Split(',').Contains(item.Type, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// A page of the grid as the library shows it: the first title of a grouped collection met (in the page's order:
    /// the newest for « Recently added ») becomes the collection's card, its other titles leave the grid; only when the
    /// collection has <see cref="Least"/> titles of this page's kind (a saga of one film and twelve series shows its film on
    /// Movies). <paramref name="placed"/>: the collections already given a card by an earlier page of the same list.
    /// Only where <see cref="Groups"/> says: under a filter, Favorites or a sort that measures a title, the titles show one by one.
    /// </summary>
    public static List<MediaItem> Collapse(IEnumerable<MediaItem> page, Index index, string types, ISet<string> placed)
    {
        var shown = new List<MediaItem>();
        foreach (var item in page)
        {
            if (index.Of(item.Id) is not { } shelf || index.CountIn(shelf, types) < Least) { shown.Add(item); continue; }
            if (placed.Add(shelf.Box.Id)) shown.Add(Card(shelf));
        }
        return shown;
    }
    /// <summary>The card of a grouped collection: its own item, with its titles (its count, progress and cover).</summary>
    public static MediaItem Card(Shelf shelf)
    {
        var watched = shelf.Titles.Count(Watched);
        return shelf.Box with
        {
            Type = "BoxSet",
            ChildCount = shelf.Titles.Count,
            Shelf = shelf.Titles,
            UserData = shelf.Box.UserData with { Played = watched == shelf.Titles.Count, PlayedPercentage = Share(shelf.Titles) * 100 },
        };
    }

    /// <summary>A film or series watched to its end.</summary>
    public static bool Watched(MediaItem title) => title.UserData.Played;
    /// <summary>How far a title is, from 0 to 1: a film by its position, a series by its episodes watched.</summary>
    public static double Progress(MediaItem title) =>
        Watched(title) ? 1 : title.Type == "Series" ? Math.Clamp((title.UserData.PlayedPercentage ?? 0) / 100, 0, 1) : title.Progress;
    /// <summary>How far the whole collection is, each title one notch of the bar.</summary>
    public static double Share(IReadOnlyCollection<MediaItem> titles) => titles.Count == 0 ? 0 : titles.Sum(Progress) / titles.Count;
    /// <summary>
    /// « UP NEXT »: the first title of the order not watched to its end, where « Resume » takes the collection up. None
    /// when all are watched (« Watch again » then starts from the first).
    /// </summary>
    public static int? UpNext(IReadOnlyList<MediaItem> ordered)
    {
        for (var i = 0; i < ordered.Count; i++) if (!Watched(ordered[i])) return i;
        return null;
    }

    /// <summary>« Collection · 17 titles » under the card.</summary>
    public static string CardLine(int titles) => L("Collection", "Collection") + "   ·   " + Count(titles, "titre", "titres", "title", "titles");
    /// <summary>« 2009 – 2019 · 14 shows · 3 movies · 100 episodes ».</summary>
    public static string Facts(IReadOnlyCollection<MediaItem> titles)
    {
        var years = titles.Select(x => x.ProductionYear).OfType<int>().ToList();
        var shows = titles.Count(x => x.Type == "Series"); var movies = titles.Count(x => x.Type == "Movie");
        var episodes = titles.Where(x => x.Type == "Series").Sum(x => x.RecursiveItemCount ?? 0);
        return string.Join("  ·  ", new[]
        {
            years.Count == 0 ? null : years.Min() == years.Max() ? years.Min().ToString(Culture) : $"{years.Min().ToString(Culture)} – {years.Max().ToString(Culture)}",
            shows > 0 ? Count(shows, "série", "séries", "show", "shows") : null,
            movies > 0 ? Count(movies, "film", "films", "movie", "movies") : null,
            episodes > 0 ? Count(episodes, "épisode", "épisodes", "episode", "episodes") : null,
        }.Where(x => x is not null));
    }
    /// <summary>« 01 », the number of a title in the order.</summary>
    public static string Number(int index) => (index + 1).ToString("00", Culture);
    /// <summary>« 2016 · 1 h 04 », « 2009 · 15 episodes » under a numbered poster.</summary>
    public static string TitleLine(MediaItem title) => string.Join("  ·  ", new[]
    {
        title.ProductionYear?.ToString(Culture),
        title.Type == "Series" ? title.RecursiveItemCount is > 0 and var n ? Count(n, "épisode", "épisodes", "episode", "episodes") : L("Série", "Show") : title.DurationLabel,
    }.Where(x => !string.IsNullOrEmpty(x)));
    /// <summary>« Titles · 17 ».</summary>
    public static string TitlesHeading(int count) => L("Titres", "Titles") + "  ·  " + count.ToString(Culture);
    /// <summary>« 25 titles · 1 collection » at the top of a grid holding cards of collections; « 1 collection » alone, never « 0 titles ».</summary>
    public static string GridCount(int titles, int collections) => collections == 0 ? Catalog.CountText(titles)
        : (titles > 0 ? Catalog.CountText(titles) + "  ·  " : "") + Count(collections, "collection", "collections", "collection", "collections");
    /// <summary>« Grouped 17 titles as “Monogatari”. », said with « Undo » when a collection takes its titles' place.</summary>
    public static string GroupedNotice(int titles, string name) => L($"{titles} titres regroupés dans « {name} ».", $"Grouped {titles} titles as “{name}”.");
    /// <summary>The first time sagas are grouped on their own: how many, said once with « Undo ».</summary>
    public static string AutomaticNotice(int titles, int collections) => collections == 1
        ? L($"{titles} titres regroupés dans une collection.", $"Grouped {titles} titles into a collection.")
        : L($"{titles} titres regroupés dans {collections} collections.", $"Grouped {titles} titles into {collections} collections.");
}

/// <summary>
/// A title page's collection row (<see cref="CollectionShelf.RowOf"/>): the whole collection in the watch order, the page's
/// title at <see cref="At"/> (-1 when the collection does not list it).
/// </summary>
public sealed record CollectionRow(MediaItem Box, List<MediaItem> Items, int At)
{
    public string Name => Box.DisplayTitle;
    /// <summary>True for the page's own title: its card does not open (the page is there already), « THIS TITLE » on it.</summary>
    public bool IsThis(int index) => index == At;
    /// <summary>« 4 of 9 » after the row's name; empty without the title in it.</summary>
    public string Place => At < 0 ? "" : L($"{(At + 1).ToString(Lang.Culture)} sur {Items.Count.ToString(Lang.Culture)}", $"{(At + 1).ToString(Lang.Culture)} of {Items.Count.ToString(Lang.Culture)}");
    /// <summary>The row's name as a screen reader says it: « Miyazaki, 4 of 9 ».</summary>
    public string Said => Place.Length == 0 ? Name : $"{Name}, {Place}";
    /// <summary>
    /// The card with « UP NEXT » and the play disc: the collection page's (the first title not watched to its end), read
    /// when asked (after this device's progress is applied); none when it is the page's own title, which only says « THIS TITLE ».
    /// </summary>
    public int? UpNext => CollectionShelf.UpNext(Items) is { } next && next != At ? next : null;
    /// <summary>The first card shown when the row opens: one title before the page's, so it is the second (0 at the start).</summary>
    public int First => Math.Max(0, At - 1);
    /// <summary>The page's title on its card: « CE TITRE » where « UP NEXT » goes, and after its name for a screen reader.</summary>
    public static string This => L("CE TITRE", "THIS TITLE");
    public static string ThisSaid => L(", ce titre", ", this title");
}
