using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Mira.Core;

public static class Json
{
    public static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };
}

public sealed record UserData
{
    public long PlaybackPositionTicks { get; set; }
    public bool Played { get; set; }
    public bool IsFavorite { get; set; }
    public double? PlayedPercentage { get; set; }
    /// <summary>A series' episodes not yet watched.</summary>
    public int? UnplayedItemCount { get; set; }
    public DateTimeOffset? LastPlayedDate { get; set; }
    public int PlayCount { get; set; }
}

public sealed record MediaItem
{
    public string Id { get; init; } = "";
    /// <summary>Jellyfin's name, without a download tool's code before it (<see cref="TitleNames"/>).</summary>
    public string Name { get; init => field = TitleNames.Clean(value ?? ""); } = "";
    public string Type { get; init; } = "Movie";
    public string? SeriesName { get; init => field = TitleNames.CleanOrNull(value); }
    public string? SeriesId { get; init; }
    public string? SeasonId { get; init; }
    /// <summary>An episode's season as Jellyfin names it (« Nisemonogatari », or « Season 2 » when it has no name of its own): <see cref="EpisodePages.Named"/>.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SeasonName { get; init; }
    public string? Overview { get; init; }
    public int? ProductionYear { get; init; }
    public int? IndexNumber { get; init; }
    public int? ParentIndexNumber { get; init; }
    public int? IndexNumberEnd { get; init; }
    /// <summary>
    /// Files of a title in several parts (« Film - cd1.mkv », « Film - cd2.mkv »), 2 or more; null for one file. Its length,
    /// stream and progress are those of the first part: <see cref="MovieParts"/>.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? PartCount { get; init; }
    public string? OriginalTitle { get; init; }
    public long? RunTimeTicks { get; init; }
    public float? CommunityRating { get; init; }
    public string[] Genres { get; init; } = [];
    public Dictionary<string, string> ImageTags { get; init; } = [];
    public string[] BackdropImageTags { get; init; } = [];
    public string? ParentBackdropItemId { get; init; }
    public string[] ParentBackdropImageTags { get; init; } = [];
    public string? SeriesPrimaryImageTag { get; init; }
    /// <summary>The BlurHash of each image, by type then tag (« Primary » → « tag » → « LEHV6n… »), parents' images included: the placeholder of <see cref="BlurHash"/>.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, Dictionary<string, string>>? ImageBlurHashes { get; init; }
    public string? ParentLogoItemId { get; init; }
    public string? ParentLogoImageTag { get; init; }
    /// <summary>The thumbnail of the episode's season, filled in by Mira (Jellyfin does not send it with the episode).</summary>
    public string? SeasonThumbImageTag { get; set; }
    public int? ChildCount { get; init; }
    /// <summary>A series' episodes (Jellyfin's count of its videos, checked on 12.1), asked for with Fields=RecursiveItemCount.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? RecursiveItemCount { get; init; }
    /// <summary>
    /// The titles of a collection grouped in the library (<see cref="CollectionShelf"/>), on its card only: its count, its
    /// progress and, without a picture of its own, the first one's poster.
    /// </summary>
    [JsonIgnore] public IReadOnlyList<MediaItem>? Shelf { get; init; }
    /// <summary>
    /// A title still downloading to the server PC, shown in the library before Jellyfin has it (« Play » plays it while it
    /// comes, <see cref="TorLink.DownloadPlays"/>): its download, and no Jellyfin title behind <see cref="Id"/>.
    /// </summary>
    [JsonIgnore] public TorLink.RelayDownload? Arriving { get; init; }
    /// <summary>
    /// A series with seasons or episodes still downloading, on its card in the grid (<see cref="TorLink.ArrivingShows"/>):
    /// one poster for all of them, which opens the series; without a Jellyfin title behind <see cref="Id"/> when the
    /// library doesn't have the series yet (<see cref="TorLink.ArrivingShow.Series"/> null).
    /// </summary>
    [JsonIgnore] public TorLink.ArrivingShow? Coming { get; init; }
    public string? OfficialRating { get; init; }
    /// <summary>Its file (a film) or folder (a series) as Jellyfin sees it, returned by the single-item request (<see cref="TitleFiles"/>).</summary>
    public string? Path { get; init; }
    /// <summary>When Jellyfin added it (« Ajouts récents »), asked for with Fields=DateCreated.</summary>
    public DateTimeOffset? DateCreated { get; init; }
    /// <summary>
    /// The day an episode aired or airs, as TheTVDB gives it (Jellyfin keeps it at midnight UTC): read for the virtual
    /// episodes of <see cref="EpisodeCalendar"/>, asked for with Fields=PremiereDate.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTimeOffset? PremiereDate { get; init; }
    /// <summary>A series' state, « Ended » or « Continuing », and the day it ended (<see cref="TitleDates.Years(MediaItem)"/>): given by a metadata provider or a tvshow.nfo, absent otherwise.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Status { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTimeOffset? EndDate { get; init; }
    /// <summary>« Virtual » for an episode Jellyfin knows of without its file (TheTVDB's extension); « FileSystem » otherwise.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LocationType { get; init; }
    /// <summary>A bonus video's kind (« BehindTheScenes », « DeletedScene »…, « Unknown » in an Extras folder); null for a title.</summary>
    public string? ExtraType { get; init; }
    /// <summary>How many bonus videos a film or series has (<see cref="JellyfinClient.ExtrasAsync"/>), returned by the single-item request.</summary>
    public int? SpecialFeatureCount { get; init; }
    /// <summary>How many trailers its folder holds (a « trailers » folder, « …-trailer.mkv »; <see cref="JellyfinClient.LocalTrailersAsync"/>), returned by the single-item request.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? LocalTrailerCount { get; init; }
    /// <summary>Its trailers on the web (YouTube, from TMDb), returned by the single-item request: opened in the browser, never in Mira (<see cref="Trailers"/>).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<RemoteTrailer>? RemoteTrailers { get; init; }
    /// <summary>
    /// The ids of the title on TMDb, IMDb, TVDb… as Jellyfin matched it (« Tmdb » → « 438631 »), asked for with
    /// Fields=ProviderIds; none when Jellyfin recognized nothing (<see cref="TitleIdentity"/>).
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, string>? ProviderIds { get; init; }
    /// <summary>Its catchphrases (« Girls meet Jazz! »), returned by the single-item request only; the first one shows under the title.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string[]? Taglines { get; init; }
    /// <summary>Cast and crew, returned by the single-item request only.</summary>
    public List<PersonInfo> People { get; init; } = [];
    /// <summary>Who made it (« Studio Ghibli », « MAPPA »), returned by the single-item request only.</summary>
    public List<StudioInfo> Studios { get; init; } = [];
    /// <summary>The files of a film or an episode, returned by the single-item request only (<see cref="MediaQuality"/>).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<MediaSource>? MediaSources { get; init; }
    /// <summary>The title's own file among its versions (<see cref="MediaSource.Own"/>); null without its files.</summary>
    [JsonIgnore] public MediaSource? OwnSource => MediaSource.Own(MediaSources, Id);
    public UserData UserData { get; set; } = new();
    [JsonIgnore] public string DisplayTitle => Type == "Episode" ? SeriesName ?? Name : Name;
    /// <summary>« S01 E04 », beside « Regarder »; nothing for an episode without a number (an OVA, an opening, a show by date), never « E01 ».</summary>
    [JsonIgnore] public string EpisodeCode => IndexNumber is { } number ? $"S{ParentIndexNumber ?? 1:00} E{number:00}" : "";
    [JsonIgnore]
    public string Subtitle => Type == "Episode"
        ? (IndexNumber is { } number ? $"S{ParentIndexNumber ?? 1:00} · E{number:00}  —  " : "") + Name
        : string.Join("  ·  ", new[] { ProductionYear?.ToString(), Type == "Series" ? L("Série", "Series") : DurationLabel }.Where(s => !string.IsNullOrEmpty(s)));
    /// <summary>
    /// Episodes left in a series already started: the count that shows new ones came out. None before its first episode
    /// is watched, where it would only repeat its length. Jellyfin 10.9 gives the share watched with RecursiveItemCount.
    /// </summary>
    [JsonIgnore]
    public int? EpisodesToWatch => Type == "Series" && !UserData.Played && UserData.PlayedPercentage > 0 && UserData.UnplayedItemCount is int count and > 0 ? count : null;
    /// <summary>The badge on the poster (« 3 », « 99+ ») and what a screen reader says of it.</summary>
    [JsonIgnore] public string? EpisodesToWatchBadge => EpisodesToWatch is { } count ? count > 99 ? "99+" : count.ToString(CultureInfo.InvariantCulture) : null;
    [JsonIgnore] public string? EpisodesToWatchText => EpisodesToWatch is { } count ? count == 1 ? L("1 épisode à voir", "1 episode to watch") : L($"{count} épisodes à voir", $"{count} episodes to watch") : null;
    [JsonIgnore] public string DurationLabel => RunTimeTicks is > 0 ? FormatDuration(TimeSpan.FromTicks(RunTimeTicks.Value)) : "";
    [JsonIgnore] public double Progress => RunTimeTicks is > 0 ? Math.Clamp((double)UserData.PlaybackPositionTicks / RunTimeTicks.Value, 0, 1) : 0;
    /// <summary>
    /// Left partway: « Reprendre », its progress line, « Continuer à regarder ». Jellyfin zeroes the position of what is
    /// watched to its end or marked watched, so a position means a viewing in progress, even on a title already watched:
    /// Jellyfin 12 keeps it watched when it is watched again, with the position of this new viewing (10.x made it unwatched
    /// as it started; checked on 12.1). Not on its last 10 % (<see cref="LibraryStore.WatchedThreshold"/>): it starts over.
    /// Nor in its first minute (5 % of a title under 20 min, <see cref="ResumeFloor"/>): a few seconds watched start over
    /// with « Regarder », as Jellyfin keeps no position under its own floor (5 min and 5 % by default).
    /// </summary>
    [JsonIgnore] public bool Resumable => UserData.PlaybackPositionTicks > 0 && UserData.PlaybackPositionTicks >= ResumeFloor && Progress < LibraryStore.WatchedThreshold;
    /// <summary>The least position worth « Reprendre »: a minute, or 5 % of a shorter title.</summary>
    [JsonIgnore] public long ResumeFloor => Math.Min(TimeSpan.TicksPerMinute, RunTimeTicks is > 0 ? RunTimeTicks.Value / 20 : TimeSpan.TicksPerMinute);
    /// <summary>The leading actors, in the order Jellyfin credits them.</summary>
    [JsonIgnore] public string[] Cast => CastPeople.Select(x => x.Name).ToArray();
    [JsonIgnore] public string[] Directors => DirectorPeople.Select(x => x.Name).ToArray();
    /// <summary>
    /// The same people with their Jellyfin id, to list their other titles: twelve, as the iPhone's title page
    /// (Credits.of), the row scrolling sideways on Windows and the Mac.
    /// </summary>
    [JsonIgnore] public PersonInfo[] CastPeople => Credited(DubbedCast.Of(People), "Actor", CastShown);
    public const int CastShown = 12;
    [JsonIgnore] public PersonInfo[] DirectorPeople => Credited(People, "Director", 3);
    private static PersonInfo[] Credited(List<PersonInfo> people, string type, int count) => people.Where(x => string.Equals(x.Type, type, StringComparison.OrdinalIgnoreCase))
        .Select(x => x with { Name = x.Name.Trim() }).Where(x => x.Name.Length > 0).DistinctBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).Take(count).ToArray();
    /// <summary>« 24 min », « 1 h 05 »: to the nearest minute (24:23 is « 24 min », 24:40 « 25 min »), at least one.</summary>
    public static string FormatDuration(TimeSpan span)
    {
        var minutes = Math.Max(1, (int)Math.Round(span.TotalMinutes, MidpointRounding.AwayFromZero));
        // « 2 hr » on the hour, never « 2 hr 0 min » (French keeps « 2 h 00 », as it is written).
        return minutes >= 60 ? L($"{minutes / 60} h {minutes % 60:00}", minutes % 60 == 0 ? $"{minutes / 60} hr" : $"{minutes / 60} hr {minutes % 60} min") : $"{minutes} min";
    }
}

/// <summary>A trailer Jellyfin knows on the web (TMDb gives YouTube's): its address and its name.</summary>
public sealed record RemoteTrailer
{
    public string? Url { get; init; }
    public string? Name { get; init; }
}

public sealed record PersonInfo
{
    public string? Id { get; init; }
    public string Name { get; init; } = "";
    public string? Role { get; init; }
    /// <summary>Their photo on Jellyfin (Items/{Id}/Images/Primary), when it has one.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PrimaryImageTag { get; init; }
    /// <summary>"Actor", "Director", "Writer", "Producer", "GuestStar"…</summary>
    public string? Type { get; init; }
}

/// <summary>A studio of a title, with its Jellyfin id to list its other titles.</summary>
public sealed record StudioInfo
{
    public string? Id { get; init; }
    public string Name { get; init; } = "";
}

public sealed record ItemsResult
{
    public List<MediaItem> Items { get; init; } = [];
    public int TotalRecordCount { get; init; }
}
/// <summary>A saga (a Jellyfin collection) seen from one of its films: its name and its other titles, in order.</summary>
/// <summary>A collection and titles of it: all of them as Jellyfin lists them, or those a title's page shows beside it (<see cref="CollectionShelf.RowOf"/>).</summary>
public sealed record Saga(MediaItem Box, List<MediaItem> Items)
{
    public string Name => Box.DisplayTitle;
}
public sealed record CatalogFilters
{
    public string[] Genres { get; init; } = [];
    public int[] Years { get; init; } = [];
}
/// <summary>Catalog filters; <paramref name="PersonId"/>: only the titles with this actor or director; <paramref name="StudioId"/>: of this studio.</summary>
/// <param name="Quality">« 4k », « hd », « sd » or null (<see cref="LibraryFilters"/>, as the next three).</param>
/// <param name="Audio">A language of <see cref="LibraryFilters.Languages"/> the title can be heard in.</param>
/// <param name="Subtitles">« any », « none » or a language.</param>
/// <param name="MinRating">The community rating at least, out of 10.</param>
/// <param name="StudioName">The name of <paramref name="StudioId"/>: Jellyfin finds nothing by the number of a studio it has no page for yet, and makes that page when asked by name.</param>
public sealed record CatalogQuery(string? Genre = null, int? Year = null, bool? Played = null, string Sort = "recent", string? PersonId = null, string? StudioId = null,
    string? Quality = null, string? Audio = null, string? Subtitles = null, int? MinRating = null, string? StudioName = null)
{
    public string CacheKey => $"{Genre}|{Year}|{Played}|{Sort}|{PersonId}|{StudioId}|{Quality}|{Audio}|{Subtitles}|{MinRating}";
    /// <summary>How many of the filters of <see cref="LibraryFilters"/> narrow the list.</summary>
    public int MoreFilters => (Quality is null ? 0 : 1) + (Audio is null ? 0 : 1) + (Subtitles is null ? 0 : 1) + (MinRating is null ? 0 : 1);
    public string Parameters => For("Movie,Series");
    /// <summary>
    /// Whether <paramref name="sort"/> is offered for a list of <paramref name="types"/>. « Dernière lecture » only on a
    /// page of films or of series: a series has no play date of its own, and on a page that mixes them Jellyfin puts
    /// every series among the titles never played, below a film watched years ago (checked on Jellyfin 12.1, 2026-12-02:
    /// DatePlayed, SeriesDatePlayed or both, a series watched today never comes first). Same rule on the iPhone (Browse.swift).
    /// </summary>
    public static bool Offered(string sort, string types) => sort != "played" || types is "Movie" or "Series";
    /// <summary>
    /// The Items parameters of these filters and of the sort, for a list of <paramref name="types"/> (Jellyfin's
    /// includeItemTypes). A descending sort gives each key its own order (one order only would be given to the title
    /// too: titles of a same year Z → A); « Dernière lecture » of series sorts them by their last episode played, a series
    /// having no play date of its own (Jellyfin 10.9 to 12.4: without it, all of them come Z → A).
    /// </summary>
    public string For(string types) => Narrowing(types) + Sorting(types);
    /// <summary>What narrows the list (genre, person, studio, year, progress, picture, languages, rating), without its order.</summary>
    public string Narrowing(string types) =>
        (string.IsNullOrWhiteSpace(Genre) ? "" : "&genres=" + Uri.EscapeDataString(Genre)) +
        (string.IsNullOrWhiteSpace(PersonId) ? "" : "&personIds=" + Uri.EscapeDataString(PersonId)) +
        (string.IsNullOrWhiteSpace(StudioId) ? "" : "&studioIds=" + Uri.EscapeDataString(StudioId) + (string.IsNullOrWhiteSpace(StudioName) || StudioName.Contains('|') ? "" : "&studios=" + Uri.EscapeDataString(StudioName))) +
        (Year is null ? "" : "&years=" + Year.Value) +
        (Played is null ? "" : "&isPlayed=" + Played.Value.ToString().ToLowerInvariant()) +
        LibraryFilters.Parameters(Quality, Audio, Subtitles, MinRating);
    /// <summary>The order of « Sort by » (never a random one: « Random » is a request of its own, <see cref="RandomTitle"/>).</summary>
    public string Sorting(string types) =>
        Sort switch
        {
            "title" => "&sortBy=SortName&sortOrder=Ascending",
            "year" => "&sortBy=ProductionYear,SortName&sortOrder=Descending,Ascending",
            "rating" => "&sortBy=CommunityRating,SortName&sortOrder=Descending,Ascending",
            "played" => (types == "Series" ? "&sortBy=SeriesDatePlayed,SortName" : "&sortBy=DatePlayed,SortName") + "&sortOrder=Descending,Ascending",
            "runtime" => "&sortBy=Runtime,SortName&sortOrder=Ascending",
            // A saga's titles in the order they came out.
            "saga" => "&sortBy=ProductionYear,PremiereDate,SortName&sortOrder=Ascending",
            _ => "&sortBy=DateCreated,SortName&sortOrder=Descending,Ascending"
        };
}
public sealed record LibrarySection(string Id, string Name, string? CollectionType)
{
    /// <summary>
    /// Jellyfin's own groupings of titles from the other libraries (its Collections, made with the sagas, and Playlists):
    /// not listed among the libraries, as on Mac and in Mira web.
    /// </summary>
    public static bool Groups(string? collectionType) => collectionType is "boxsets" or "playlists";
    /// <summary>
    /// The libraries Mira shows films and series of: Films, Séries and mixed ones (no type, or « mixed »). Music, home
    /// videos, photos, books and live TV hold neither (Mira asks for Movie and Series): never listed, never an empty page.
    /// </summary>
    public static bool Browsed(string? collectionType) => collectionType is null or "movies" or "tvshows" or "mixed";
    /// <summary>A library to list on the page of films (<paramref name="series"/> false) or of series: its own kind, or mixed.</summary>
    public static bool Holds(string? collectionType, bool series) => Browsed(collectionType) && collectionType != (series ? "movies" : "tvshows");
}
/// <summary>A server library with its folders, as returned by Library/VirtualFolders (ItemId: what a policy names).</summary>
public sealed record VirtualFolder(string Name, string? CollectionType, string[] Locations, string? ItemId = null);
public sealed record AuthUser(string Id, string Name);
public sealed record AuthenticationResult(string AccessToken, AuthUser User, string? ServerId = null);
public sealed record Connection(string Server, string UserId, string UserName, string Token, string DeviceId)
{
    /// <summary>The server's own id (System/Info/Public), the same at every address: how it is found again once the box gives its PC another one (<see cref="ServerMove"/>).</summary>
    public string? ServerId { get; init; }
    /// <summary>The address signed in at, when Jellyfin has since moved to <see cref="Server"/>: what names this account's data on this computer.</summary>
    public string? Origin { get; init; }
    /// <summary>Its home address while Jellyfin is reached through Tailscale away from home (<see cref="Server"/> is then its Tailscale address): gone back to as soon as it answers.</summary>
    public string? Home { get; init; }
    /// <summary>This account's proof key from Mira's extension (<see cref="ServerProof"/>): what a server found at another address must sign with before the token goes there.</summary>
    public string? ServerProof { get; init; }
    /// <summary>
    /// How many characters the password typed at sign-in (or last changed in Mira) had: never the password itself. Jellyfin
    /// keeps only its hash, so this is how « Security » knows an administrator's own password is short.
    /// </summary>
    public int? PasswordLength { get; init; }
    /// <summary>The address that names this account's cache, artwork and copies: the one signed in at, wherever Jellyfin went since.</summary>
    [JsonIgnore] public string Account => Origin ?? Server;
}
public sealed record MediaStream
{
    public int Index { get; init; }
    public string Type { get; init; } = "";
    public string? Codec { get; init; }
    public string? Language { get; init; }
    public string? DisplayTitle { get; init; }
    public bool IsExternal { get; init; }
    /// <summary>An external subtitle's file on the server: tells one just kept from the others (<see cref="JellyfinSubtitles.Arrived"/>).</summary>
    public string? Path { get; init; }
    public string? DeliveryUrl { get; init; }
    public int? Width { get; init; }
    public int? Height { get; init; }
    /// <summary>« SDR », « HDR »; VideoRangeType is finer: « HDR10 », « HDR10Plus », « HLG », « DOVI », « DOVIWithHDR10 »…</summary>
    public string? VideoRange { get; init; }
    public string? VideoRangeType { get; init; }
    /// <summary>An audio track's channels (2, 6…).</summary>
    public int? Channels { get; init; }
    public string? Title { get; init; }
    /// <summary>
    /// The name mpv gets for a subtitle Mira adds: an external file's own title only (« Signs »), never Jellyfin's
    /// « 0 - French - SUBRIP - External », where « 0 » came from « .fre.0.srt » (Dell, 2026-12-09): the menu then names it
    /// by its language, « external file » beside it, as the file's own tracks. Never empty: mpv then takes the address's
    /// file name (« Stream.subrip », Dell, 2026-12-09), so a file without a title of its own gets its language's name.
    /// </summary>
    [JsonIgnore]
    public string AddedTitle => !IsExternal ? DisplayTitle ?? "" : Title?.Trim() is { Length: > 0 } title && !title.All(char.IsAsciiDigit) ? title
        : PlayerText.Language(Language) ?? Lang.L("Sous-titres", "Subtitles");
    public bool IsForced { get; init; }
    /// <summary>The file marks the track as its default one.</summary>
    public bool IsDefault { get; init; }
    /// <summary>A subtitle track in text (SubRip, ASS, WebVTT): sent beside a conversion; the others are pictures, drawn into it.</summary>
    public bool IsTextSubtitleStream { get; init; }
    /// <summary>How a subtitle track comes with the stream PlaybackInfo chose: « Embed » (in the file), « External » (at <see cref="DeliveryUrl"/>), « Encode » (drawn into the picture).</summary>
    public string? DeliveryMethod { get; init; }
}
public sealed record MediaSource
{
    /// <summary>
    /// The file of the title <paramref name="itemId"/> among its versions (a film in several editions or qualities): the
    /// source with the title's id, else the first, else none. It is what Jellyfin keeps the title's length, progress,
    /// « watched », chapters and segments of, and what <c>Items/{id}/Download</c> sends. Jellyfin 10.9 lists the
    /// versions widest first, the title's own anywhere among them, and 10.10 still answers PlaybackInfo so (12 lists it
    /// first everywhere): the first one played or kept another version than the one Jellyfin counts.
    /// </summary>
    public static MediaSource? Own(IReadOnlyList<MediaSource>? sources, string itemId) =>
        sources?.FirstOrDefault(x => string.Equals(x.Id, itemId, StringComparison.OrdinalIgnoreCase)) ?? sources?.FirstOrDefault();
    public string Id { get; init; } = "";
    public string? Container { get; init; }
    public string? Path { get; init; }
    public string? Protocol { get; init; }
    /// <summary>The file's size in bytes, when Jellyfin knows it.</summary>
    public long? Size { get; init; }
    /// <summary>The file's bitrate in bits per second, when Jellyfin knows it.</summary>
    public long? Bitrate { get; init; }
    public List<MediaStream> MediaStreams { get; init; } = [];
    /// <summary>What PlaybackInfo decided for the device profile it was sent (<see cref="ServerStreams"/>): the file as it is, or its conversion at <see cref="TranscodingUrl"/>.</summary>
    public bool SupportsDirectPlay { get; init; }
    public string? TranscodingUrl { get; init; }
    public int? DefaultAudioStreamIndex { get; init; }
}
public sealed record PlaybackInfo
{
    public string PlaySessionId { get; init; } = "";
    public List<MediaSource> MediaSources { get; init; } = [];
    public string? ErrorCode { get; init; }
}
public sealed record PlaybackReport
{
    public string ItemId { get; init; } = "";
    public string MediaSourceId { get; init; } = "";
    public string PlaySessionId { get; init; } = "";
    public long PositionTicks { get; init; }
    public bool IsPaused { get; init; }
    public bool IsMuted { get; init; }
    public int VolumeLevel { get; init; } = 80;
    public bool CanSeek { get; init; } = true;
    public string PlayMethod { get; init; } = "DirectPlay";
    public string RepeatMode { get; init; } = "RepeatNone";
}
public sealed record PendingReport(long Id, string Kind, PlaybackReport Report);
/// <summary>Jellyfin's library scan: Progress from 0 to 100 while it runs; LastEnded, when the previous one finished.</summary>
public sealed record LibraryScan(bool Running, double? Progress, DateTimeOffset? LastEnded);
public sealed class PlayerSettings
{
    /// <summary>
    /// The usual choice wherever the file says « null », or in a list holds nothing (changed by hand, or half brought
    /// back): Mira never writes one, and a text it counts on closed it as it opened.
    /// </summary>
    public void FillMissing() => FillMissing(this, new PlayerSettings());
    private static void FillMissing(object settings, object usual)
    {
        foreach (var choice in settings.GetType().GetProperties())
        {
            if (choice is not { CanRead: true, CanWrite: true }) continue;
            var (said, other) = (choice.GetValue(settings), choice.GetValue(usual));
            if (said is null) choice.SetValue(settings, other);
            else if (said is System.Collections.IList list) { for (var i = list.Count - 1; i >= 0; i--) if (list[i] is null) list.RemoveAt(i); }
            else if (said is Discord.DiscordSettings && other is not null) FillMissing(said, other);
        }
    }

    /// <summary>Language of Mira chosen in its settings, "en" or "fr" (<see cref="Lang"/>); empty until chosen: the one chosen at
    /// installation, else the system's.</summary>
    public string Language { get; set; } = "";
    public string MpvPath { get; set; } = "";
    public double Volume { get; set; } = 80;
    public string AudioLanguage { get; set; } = DefaultAudioLanguage;
    public string SubtitleLanguage { get; set; } = DefaultSubtitleLanguage;
    /// <summary>
    /// The account (its Jellyfin user id) whose choices these settings hold: the two languages above and
    /// <see cref="AutoSkip"/> follow it from one device to another, and a PC may open several (<see cref="AccountChoices.Open"/>).
    /// Empty: none said (0.9.34 and before, or nobody signed in yet).
    /// </summary>
    public string ChoicesOf { get; set; } = "";
    /// <summary>
    /// The tracks preferred before any choice: an anime's original Japanese first, then the device's language, then English
    /// (an English or French device: Mira's language, then the other one; <see cref="TrackLanguages"/>).
    /// A profile keeps what it saved: only a new one, or a device that never chose, takes the order of its language.
    /// </summary>
    public static string DefaultAudioLanguage => TrackLanguages.DefaultAudio;
    public static string DefaultSubtitleLanguage => TrackLanguages.DefaultSubtitles;
    /// <summary>Whether the tracks are wanted in French (<see cref="TrackLanguages.InFrench"/>).</summary>
    [JsonIgnore] public bool PrefersFrench => TrackLanguages.InFrench(AudioLanguage, SubtitleLanguage);
    /// <summary>The languages listened in (<see cref="TrackLanguages.Spoken"/>).</summary>
    [JsonIgnore] public IReadOnlyList<string> SpokenLanguages => TrackLanguages.Spoken(AudioLanguage);
    public bool HardwareDecoding { get; set; } = true;
    /// <summary>« Image » of Mira for Windows and Mac (<see cref="PictureQuality"/>): « standard », « cinema » or « max ».</summary>
    public string Picture { get; set; } = PictureQuality.Cinema;
    /// <summary>
    /// Mira for Mac: how far it went to get the picture back after mpv drew it grey (0: never; 1: screen colours off;
    /// 2: and hardware decoding; 3: drawn without OpenGL). Kept for the next playbacks until « Image » is chosen again.
    /// </summary>
    public int VideoRepair { get; set; }
    /// <summary>Mira for Mac: the size of the grids' posters, pinched on the trackpad or ⌘+ / ⌘− (<see cref="Trackpad.Zoom"/>), 1 as made.</summary>
    public double GridZoom { get; set; } = 1;
    /// <summary>« Sortie audio » of Mira for Windows (<see cref="AudioOutput"/>): mpv's device name, « auto » for Windows' default.</summary>
    public string AudioDevice { get; set; } = AudioOutput.Default;
    /// <summary>The device's name as Windows gave it, shown while it is unplugged.</summary>
    public string AudioDeviceLabel { get; set; } = "";
    public string AudioChannels { get; set; } = AudioOutput.AutoChannels;
    /// <summary>« off », « optical » or « hdmi » (<see cref="AudioOutput.Codecs"/>).</summary>
    public string AudioPassthrough { get; set; } = AudioOutput.Off;
    /// <summary>« Son de nuit » (<see cref="Mira.Core.NightSound"/>): loud passages brought down, quiet ones raised; kept for the next videos.</summary>
    public bool NightSound { get; set; }
    /// <summary>Réglages → « Sound delay » (mpv's audio-delay, seconds, <see cref="AudioOutput.Delay"/>): kept for the next videos.</summary>
    public double AudioDelay { get; set; }
    /// <summary>
    /// Réglages → « Keep loaded subtitles on Jellyfin » (in the player's menu until panel A, 2026-12-10): a file loaded is
    /// sent to Jellyfin at once, which every device then offers (<see cref="JellyfinSubtitles"/>). On by default: an offer
    /// made after the file was chosen was never seen behind the video (ogsas, 2026-11-20).
    /// </summary>
    public bool KeepLoadedSubtitles { get; set; } = true;
    /// <summary>Told once that the window's cross keeps Mira by the clock while it works (Windows, <c>MainWindow.Windows.cs</c>).</summary>
    public bool CloseKeptTold { get; set; }
    /// <summary>« Ouvrir Mira à l’ouverture de session » (Windows, PC of Jellyfin, <see cref="SignInStart"/>): on by default.</summary>
    public bool OpenAtSignIn { get; set; } = true;
    /// <summary>« Grouped N titles into M collections » said once, the first time sagas were grouped on their own (CollectionShelf).</summary>
    public bool CollectionsGroupedTold { get; set; }
    public bool AutoNext { get; set; } = true;
    /// <summary>The player's time shows what is left (« −26:30 / 40:12 ») instead of what is played: a click on the time (<see cref="PlayerTime"/>).</summary>
    public bool TimeLeft { get; set; }
    /// <summary>« Tu regardes toujours ? » (<see cref="Mira.Core.StillWatching"/>): after 3 episodes in a row untouched, the next one waits for an answer.</summary>
    public bool StillWatching { get; set; } = true;
    /// <summary>« Bande-annonce avant le film » (<see cref="Trailers.PlaysFirst"/>): a film started from the beginning plays its trailer kept on the server first.</summary>
    public bool TrailerFirst { get; set; }
    /// <summary>« Cacher les spoilers » (<see cref="Spoilers"/>): episodes not started yet show a blurred picture and no summary.</summary>
    public bool HideSpoilers { get; set; }
    /// <summary>« Montrer les épisodes manquants » (<see cref="EpisodeShelf"/>): aired episodes the library lacks, between a season's own and as absent seasons; off, only those coming.</summary>
    public bool ShowMissingEpisodes { get; set; } = true;
    /// <summary>Openings and recaps jumped over without a press, where Jellyfin's segments or the file's chapters mark them.</summary>
    public bool AutoSkip { get; set; }
    public int SubtitleSize { get; set; } = SubtitleStyle.DefaultSize;
    /// <summary>« Aspect des sous-titres » (<see cref="SubtitleStyle"/>, <see cref="SubtitleLook"/>): a background behind the text
    /// (dark, or plain black with <see cref="SubtitleBlack"/>: 0.9.33 and before know only the first), its font, colour and
    /// outline, bold, and mpv's sub-pos.</summary>
    public bool SubtitleBackground { get; set; }
    public bool SubtitleBlack { get; set; }
    public string SubtitleFont { get; set; } = Core.SubtitleFont.Standard;
    public string SubtitleOutline { get; set; } = SubtitleStyle.Thin;
    public string SubtitleColor { get; set; } = SubtitleStyle.White;
    public bool SubtitleBold { get; set; }
    public int SubtitleHeight { get; set; } = 100;
    public bool ShowProgress { get; set; } = true;
    public bool ReduceMotion { get; set; }
    /// <summary>« Mode canapé » (<see cref="Couch"/>): full screen, larger pages, the arrow keys and a controller everywhere. Mira for Windows and Mac.</summary>
    public bool CouchMode { get; set; }
    public string PosterDensity { get; set; } = "Comfortable";
    public bool RememberPosition { get; set; } = true;
    /// <summary>« Reprendre un peu avant »: seconds a title resumes before where it was left (<see cref="PlaybackSession.ResumeBack"/>); 0: exactly there.</summary>
    public int ResumeBack { get; set; } = 5;
    /// <summary>« Qualité » (<see cref="StreamQuality"/>): « auto », « max », or a bitrate in bits per second (« 6000000 »).</summary>
    public string Quality { get; set; } = StreamQuality.Auto;
    public bool HeroAutoPlay { get; set; } = true;
    /// <summary>« Accueil à ta main »: the home page's rows, in order, « - » before one put away (<see cref="HomeLayout"/>); empty: as Mira shows them.</summary>
    public string HomeRows { get; set; } = "";
    /// <summary>The sort chosen on each page of the library, kept from one launch to the next (<see cref="SavedSorts"/>); empty: each page's default.</summary>
    public string Sorts { get; set; } = "";
    /// <summary>Checks GitHub for new versions, downloads them and installs them when Mira closes. On the Mac: asks GitHub at
    /// each launch and says when one is out (« Rechercher les nouvelles versions »).</summary>
    public bool AutoUpdate { get; set; } = true;
    /// <summary>
    /// « Tailscale intégré » signed in from this device: its node starts with Mira and stops with it. False (default)
    /// until the person signs in, and again once they sign out: before that, nothing goes to Tailscale.
    /// </summary>
    public bool Tailnet { get; set; }
    /// <summary>The optional outage setting of « Tailscale intégré » (TailnetText.Outage) hidden by the person: never shown again.</summary>
    public bool TailnetOutageHidden { get; set; }
    /// <summary>The first name this PC last joined a friend's party with (a guest of another Jellyfin): offered the next time.</summary>
    public string PartyName { get; set; } = "";
    /// <summary>TorLink folder; empty: found through its shortcuts.</summary>
    public string TorLinkPath { get; set; } = "";
    public bool TorLinkAutoImport { get; set; } = true;
    /// <summary>TorLink turned on or off in the Downloads page; null until chosen: on when a TorLink is already installed.</summary>
    public bool? TorLinkActive { get; set; }
    /// <summary>
    /// False (default): the download moves into the library. True: a hard link on the same drive, so TorLink keeps
    /// sharing it. Replaces TorLinkKeepSeeding (on by default before 0.5.7), which saved profiles leave behind: they move too.
    /// </summary>
    public bool TorLinkKeepShared { get; set; }
    /// <summary>
    /// On the PC of Jellyfin: searches and downloads sent from Mira web by an administrator of Jellyfin
    /// (« Télécharger sur le PC serveur ») are run here, by TorLink without a window.
    /// </summary>
    public bool TorLinkRemote { get; set; } = true;
    /// <summary>
    /// On the PC of Jellyfin: searches ask Mira's own sites too (Knaben, AnimeTosho, Torrents-CSV: TorLink.SearchSources),
    /// beside TorLink's, many of which a box's DNS refuses. Off: TorLink's sites alone, as before 0.9.8.
    /// </summary>
    public bool TorLinkMoreSources { get; set; } = true;
    /// <summary>
    /// The Downloads page on the PC of Jellyfin: false (default) Mira's own screen, the one of Mira web (search, best
    /// release of each title, progress); true TorLink's own interface, in its terminal.
    /// </summary>
    public bool TorLinkTerminal { get; set; }
    /// <summary>
    /// Where Mira's qBittorrent downloads (private trackers), chosen the first time it starts beside the library
    /// (<see cref="TorLink.QBittorrentHistory.DownloadFolder"/>) and kept: qBittorrent goes on sharing from there.
    /// </summary>
    public string QBittorrentFolder { get; set; } = "";
    /// <summary>The VPN adapter Mira's qBittorrent goes through, once seen connected (<see cref="TorLink.QBittorrentNetwork.Choose"/>); empty: none seen.</summary>
    public string QBittorrentVpn { get; set; } = "";
    /// <summary>« Download without the VPN »: qBittorrent goes through any adapter, VPN or not.</summary>
    public bool QBittorrentVpnOff { get; set; }
    /// <summary>Manual library folders; empty: the folders of the Jellyfin libraries.</summary>
    public string TorLinkMoviesFolder { get; set; } = "";
    public string TorLinkSeriesFolder { get; set; } = "";
    public string TorLinkAnimeFolder { get; set; } = "";
    /// <summary>The last version whose welcome or "what's new" screen this profile went past; empty before 0.5.5.</summary>
    public string SeenVersion { get; set; } = "";
    /// <summary>The version of Mira and the Jellyfin server for which Jellyfin's repository of Mira web was last found
    /// or moved where it should be (<see cref="ExtensionUpkeep"/>: « 0.7.5 http://192.168.1.20:8096/ »); empty before 0.7.5.</summary>
    public string MiraWebUpdated { get; set; } = "";
    /// <summary>The same, once Jellyfin serves that version of Mira web or a newer one (after its restart); empty before 0.7.9.</summary>
    public string MiraWebServed { get; set; } = "";
    /// <summary>
    /// The Jellyfin version and graphics drivers (<see cref="GpuRecheck.Fingerprint"/>) for which a conversion on the card
    /// last worked, and the failed tries since they changed; empty and 0 before 0.7.9.
    /// </summary>
    public string GpuCheckedFor { get; set; } = "";
    /// <summary>The server for which Mira turned the timeline's previews on by itself, the light way: never again for it (turned off in Jellyfin, they stay off).</summary>
    public string TrickplayAutoFor { get; set; } = "";
    /// <summary>The server whose library scans Mira made light by itself (<see cref="JellyfinClient.LightScans"/>): never again for it, a number chosen in Jellyfin later kept.</summary>
    public string ScansLightFor { get; set; } = "";
    /// <summary>
    /// The server whose film and series libraries Mira set to keep their metadata beside the files (<see cref="MetadataBeside"/>):
    /// never again for it (turned off in Jellyfin, it stays off); the one whose earlier metadata is all written there;
    /// when Mira last asked Jellyfin for the titles still without an NFO (at most once a week). Empty before 0.9.13.
    /// </summary>
    public string MetadataBesideFor { get; set; } = "";
    public string MetadataBesideDoneFor { get; set; } = "";
    public DateTimeOffset? MetadataBesideAskedAt { get; set; }
    /// <summary>The server where Mira made TheTVDB the first source of the series' names (<see cref="JellyfinClient.UseTvdbForSeriesAsync"/>), once its plugin was loaded: never again for it.</summary>
    public string TvdbTitlesFor { get; set; } = "";
    public int GpuFailures { get; set; }
    /// <summary>
    /// The fingerprint for which Mira last tried the card by itself (Jellyfin on the processor), and whether the person
    /// put Jellyfin back on the processor (« Revenir au processeur »): then never tried by itself again.
    /// </summary>
    public string GpuTriedFor { get; set; } = "";
    public bool GpuKeptOff { get; set; }
    /// <summary>The window's size (outside fullscreen and the mini-player) and state when Mira last closed; 0: never saved.</summary>
    public double WindowWidth { get; set; }
    public double WindowHeight { get; set; }
    public bool WindowMaximized { get; set; }
    /// <summary>The top-left corner of the window outside maximized and minimized: in device pixels of the virtual screen on
    /// Windows, in points on the Mac; null before 0.7.5 (Mac: before 0.9.5) or when it was never saved. Checked against
    /// the screens present at startup.</summary>
    public double? WindowX { get; set; }
    public double? WindowY { get; set; }
    /// <summary>« Image dans l’image » (<see cref="PictureInPicture"/>): where its window was left, its top-left corner in
    /// device pixels (Windows; points on the Mac) and its width in device-independent pixels; null and 0: never moved.</summary>
    public double? PipX { get; set; }
    public double? PipY { get; set; }
    public double PipWidth { get; set; }
    /// <summary>The guide opened once already: it is not offered again after a connection.</summary>
    public bool GuideSeen { get; set; }
    /// <summary>Windows: a notice when an episode of a series this account follows arrives on Jellyfin (<see cref="NewEpisodes"/>).</summary>
    public bool EpisodeNotices { get; set; } = true;
    /// <summary>Where each account's last look for those notices stopped (<see cref="NewEpisodes.Look"/>), by « server user »: a profile opened again hears of what came meanwhile.</summary>
    public Dictionary<string, EpisodeMark> EpisodeMarks { get; set; } = [];
    /// <summary>Before 1.0, that mark for the last account looked at alone; still read for it (<see cref="NewEpisodes.MarkOf"/>). Its account, and Jellyfin's date of the newest episode seen.</summary>
    public string EpisodesSeenFor { get; set; } = "";
    public DateTimeOffset? EpisodesSeenUntil { get; set; }
    /// <summary>The episodes that look listed, dated up to a week before its mark (<see cref="NewEpisodes.Known"/>); null when it could not list them all.</summary>
    public List<string>? EpisodesKnown { get; set; }
    /// <summary>« Sécurité »: what « Passer » or « Oui, je le garde » quieted, and when (« account:<id> », « device:<id> »), for 30 days (<see cref="Family.AccountSecurity.Quiet"/>).</summary>
    public Dictionary<string, DateTimeOffset> SecurityQuiet { get; set; } = [];
    /// <summary>Windows: where « Garder sur ce PC » puts new copies (<see cref="OfflineCopies"/>); empty: « offline » in the profile.</summary>
    public string OfflineFolder { get; set; } = "";
    /// <summary>Every other folder copies were put in: choosing another leaves the earlier copies listed where they are.</summary>
    public List<string> OfflineFolders { get; set; } = [];
    /// <summary>Windows, on the PC of Jellyfin: the folder its backups are also copied to (<see cref="JellyfinBackups"/>); empty: none.</summary>
    public string JellyfinBackupFolder { get; set; } = "";
    /// <summary>When the rescue catalog (<see cref="RescueCatalog"/>) was last written, for which server.</summary>
    public DateTimeOffset? RescueCatalogSavedAt { get; set; }
    public string RescueCatalogFor { get; set; } = "";
    /// <summary>Drives said « only unplugged » in the rescue guide: not asked again until they answer, then stop again.</summary>
    public List<string> RescueUnplugged { get; set; } = [];
    /// <summary>Drives said gone for good (<see cref="RescueWatch.Gone"/>): never asked about nor catalogued again, until one answers.</summary>
    public List<string> RescueGone { get; set; } = [];
    /// <summary>Files checked over time (<see cref="FileChecks"/>), on Jellyfin's PC: on unless turned off in Library care.</summary>
    public bool FileChecksOn { get; set; } = true;
    /// <summary>Disk health (<see cref="DiskHealth"/>): each disk's damaged sectors, one sample a day; « Later » on the Home banner, for which disk and state, until when.</summary>
    public List<DiskSample> DiskHistory { get; set; } = [];
    public string DiskLaterFor { get; set; } = "";
    public DateTimeOffset? DiskLaterUntil { get; set; }
    /// <summary>« Ask me later » in the rescue guide: not before then.</summary>
    public DateTimeOffset? RescueAskLater { get; set; }
    /// <summary>When Mira first read Jellyfin's backups (the reminder's clock while there is none), and when it last reminded; null until then.</summary>
    public DateTimeOffset? JellyfinBackupWatchedSince { get; set; }
    public DateTimeOffset? JellyfinBackupRemindedAt { get; set; }
    /// <summary>
    /// The newer Jellyfin winget's catalogue gave at the last look (« 12.3 »; empty: none, <see cref="JellyfinReleases"/>),
    /// when that was, and the last one a notice said.
    /// </summary>
    public string JellyfinRelease { get; set; } = "";
    public DateTimeOffset? JellyfinReleaseCheckedAt { get; set; }
    public string JellyfinReleaseSaid { get; set; } = "";
    /// <summary>Réglages → Confidentialité: winget's catalogue on GitHub asked once a day for a newer Jellyfin; false: never asked.</summary>
    public bool JellyfinReleaseCheck { get; set; } = true;
    /// <summary>Réglages → Discord (<see cref="Mira.Core.Discord.DiscordPresence"/>): what the Discord app of this computer shows of what plays; off by default.</summary>
    public Discord.DiscordSettings Discord { get; set; } = new();
}
