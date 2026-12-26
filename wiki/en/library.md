---
title: Your library
short: Your library
description: Home, films and series, search, favourites, collections, and titles kept on your device to watch offline.
platforms: Windows, Mac, iPhone
---

## Home

Home opens on a large banner: the first two titles you are watching, then the latest additions (one per show). Then comes **Continue watching**: the films and series you started, the most recent first, one card per series, with the time left. Below come the next episodes, recently added titles and the rows you chose. {until 0.9.34}

Home opens on a large picture: a recent addition first, then by turns a title you are watching and another addition (on iPhone, your first two titles, then the additions). On Windows and Mac, it fills the window and **Continue watching** lies on it, whole: the films and series you started, the most recent first, one card per series, with the time left. Below come recently added titles and the rows you chose. {since 0.9.34}

- **Home rows** (Settings → Home & library) lets you reorder rows or hide them, including a "New in…" row per library. The layout is kept per device.
- Right-click a card in Continue watching (long press on iPhone) and choose **Remove from Continue watching** to forget it until you play it again. **Undo** puts it back.
- **See all**, at the end of a row that is cut short, opens the whole of it.
- When people of your server are watching together, the banner says who ("Watch with Sam and Noa") with **Join** (Windows, Mac). See [Watch together](together.md).

## Movies and series

**Movies** and **Shows & anime** each have their own page, with genre chips, filters (genre, year, progress, library, picture, rating, audio language, subtitles) and sorting (added, title, year, rating, last played, shortest first). **Favorites** is a filter too. **Random**, beside it (on Your library too), opens the page of a title drawn among those of the page, with its filters, never the same twice in a row: nothing plays until you choose.

Filters add up: "4K, not watched, French audio" is one list. **Picture** is 4K, HD (720p and 1080p) or SD; a show counts by its episodes. **Rating** is the community rating (TMDb's, out of 10) at least. **Audio language** and the languages under **Subtitles** need Jellyfin 12 or later (older versions can't filter by language, so Mira doesn't offer it); **With subtitles** and **Without subtitles** count the files beside the video too. For movies, they and **Picture** work with every version; for shows, they need Jellyfin 12 or later as well. A file whose audio has no language tag isn't found by a language.

```figure movies
The Movies page: a row of buttons, the genres, then the posters.
1. **Filter** | Genre, year, progress, picture, languages
2. **Sort by** | Added, title, year, rating, shortest first
3. Genres | One click for the most common ones
4. **Random** | Opens a title of the page, drawn for you
5. **Favorites** | Only the ones with a heart
```

If your account sees Downloads, a title still on its way comes first on the page, with how far it is (Windows, Mac). Press it to [watch it while it arrives](downloads.md#watch-now).

On a series' poster, a number says how many episodes are left to watch: a new episode of a series you follow shows up in the library.

A title's page shows the picture of the file you would play ("4K · HDR10", "1080p") and the time it would end if you started now. On a series, it shows the next episode ("Resume · S01 E07"), and its episodes as a grid of pictures, the seasons as pills above: the episode **Play** plays is framed in white with **UP NEXT**, a watched one has a check on its picture, one begun its progress bar. A click on a picture plays the episode; on its name, it opens the episode's page. Below: the cast and crew (a click shows their titles in your library), the extras (making-of, deleted scenes; trailers have [their own button](library.md#trailers)), similar titles and the title's collection: all its titles in your order, this one marked **THIS TITLE**, the next to watch **UP NEXT**, and "4 of 9" after the collection's name, which opens its page. {until 0.9.34}
A title's page shows the picture of the file you would play ("4K · HDR10", "1080p") and the time it would end if you started now. On a series, it shows the next episode ("Resume · S01 E07"; on Windows and Mac, hover the button to see when it ends), its summary on two lines (**Read more** opens it), and its episodes as a grid of pictures, the seasons as pills above (a ▶ marks the season to go on with): the episode **Play** plays is framed in white with **UP NEXT**, a watched one has a check on its picture, one begun its progress bar. A click on a picture plays the episode; on its name, it opens the episode's page. Below: the cast and crew (a click shows their titles in your library), the extras (making-of, deleted scenes; trailers have [their own button](library.md#trailers)), similar titles and the title's collection: all its titles in your order, this one marked **THIS TITLE**, the next to watch **UP NEXT**, and "4 of 9" after the collection's name, which opens its page. {since 0.9.34}

```figure title
A film's page: its picture and its summary, then **Resume** and a row of round buttons.
1. **Resume** | From where you stopped, with the time left
2. **From the beginning** | Starts the title over
3. [**Watch together**](together.md) | A group, and a link to send
4. **Favorite** | A heart, and a row on Home
5. **Watched** | Marks the title yourself
6. [**Keep**](library.md#watch-without-a-connection) | On this PC, Mac or iPhone, to watch without a connection
7. [**Trailer**](library.md#trailers) | From your server, or in your browser
8. **⋮** More | Everything else: collections, **Identify…**
9. **Your copy** | The picture and the languages of your file
```

The buttons next to **Play** keep their shape and only change state: **Favorite**, **Watched**, and **Keep on this PC** (Windows) or **Keep on this Mac**. Their names show on hover. {until 0.9.34}
The buttons next to **Play** keep their shape and only change state: **Favorite**, **Watched**, and **Keep on this PC** (Windows) or **Keep on this Mac**. Their names show on hover. On a series, on Windows and Mac, **⋮** holds the rest: **Follow…**, **Keep season 2 on this PC**, the trailer. How many seasons, the picture and the size are lower on the page, under **YOUR COPY**. {since 0.9.34}

```figure episodes
A series' episodes, each with its picture, its name and its summary.
1. **Season 2** | The other seasons, side by side
2. **2 of 9 watched** | Click it to mark the whole season
3. A check | Watched
4. **UP NEXT** | The one **Play** plays, and how far you are
5. Its name | Opens the episode's own page
```

## Trailers

When a title has a trailer, a **Trailer** button shows on its page (on iPhone, in **…**). A trailer kept on your server plays in Mira, like a film: put it in a `trailers` folder next to the film, or name it `Film (2020)-trailer.mkv`. Otherwise, Jellyfin often knows one on YouTube (from TMDb): the button says so ("Trailer on YouTube, in your browser") and opens it in your browser, never in Mira. {until 0.9.34}
When a title has a trailer, a **Trailer** button shows on its page (in **⋮** for a series on Windows and Mac; on iPhone, in **…**). A trailer kept on your server plays in Mira, like a film: put it in a `trailers` folder next to the film, or name it `Film (2020)-trailer.mkv`. Otherwise, Jellyfin often knows one on YouTube (from TMDb): the button says so ("Trailer on YouTube, in your browser") and opens it in your browser, never in Mira. {since 0.9.34}

With **Settings → Playback & subtitles → Trailer before the film** (Windows and Mac, off by default), a film started from the beginning plays its trailer kept on your server first, as at the cinema; **Skip trailer** goes straight to the film. Never a trailer from the web, never when resuming, never in a group.

## Marking watched

A title counts as watched when it ends, when you stop past 90 %, or when you go to the next episode from the credits. You can also mark it by hand, from its page or its menu (right-click, or long press). Over a season's episodes, its counter (“2 of 6 watched”) says where you are; click it to mark the whole season watched at once, or unwatched once it all is. {until 0.9.34}
A title counts as watched when it ends, when you stop past 90 %, or when you go to the next episode from the credits. You can also mark it by hand, from its page or its menu (right-click, or long press). Over a season's episodes, its counter (“2 of 6 watched”, or “6 episodes” before you start) says where you are; click it to mark the whole season watched at once, or unwatched once it all is. **⋮** beside it holds the rest: the season's size on the server, its subtitles and their sync. {since 0.9.34}

## Spoilers

In **Settings → Home & library**, **Hide spoilers** (off by default) blurs the picture of an episode you have not started and replaces its summary with "Not watched yet": its name and number stay. On the wide cards (**Continue watching**, **Up next**), an unstarted episode shows its season's picture. Started or watched: everything comes back. The hidden picture is not even downloaded.

## Missing and coming episodes

With TheTVDB's plugin on your Jellyfin (**Settings → Server → Library care → Missing episodes and air dates** in Mira for Windows turns it on, for an administrator), a series' page shows what your library doesn't have, each where it belongs. Episodes that aired and aren't in your library are one hollow tile between those you have ("E3–4", "Not in your library", "Aired Oct 25 – Nov 1"); **Show all** opens it into one tile each. The next episode to come out is a hollow tile at its place, with its day. A season you have none of is in the season list ("Season 1 · not in library"), shown as a card that tells how many episodes it has and when they aired. Nothing to play, nothing urgent: **Settings → Home & library → Show missing episodes** off keeps only the coming ones.

With TheTVDB's plugin on, series and anime also take their names, season names and episode titles from TheTVDB (films and pictures keep TMDb's), and each series is shown in the TheTVDB episode order its files follow: aired, DVD, absolute (1 to 500) or alternate (a pack numbered after the novels, for instance). An order you chose yourself in Jellyfin is kept.

## Play on another device

On iPhone, **…** on a title → **Play on…** lists the Jellyfin apps that can be controlled (Mira for Windows or Mac, a TV app): the title starts there, and a remote then pauses, seeks and sets the volume. Mira for Windows and Mac show up in that list on their own while they are open.

## Search

<kbd>Ctrl</kbd> + <kbd>K</kbd> or <kbd>Ctrl</kbd> + <kbd>F</kbd> on Windows, <kbd>⌘</kbd> + <kbd>F</kbd> on Mac. From two letters, Mira shows the people (actors, directors) whose name matches, then titles, episodes, collections and studios. An episode found this way opens its show at the right season, its tile marked **YOUR SEARCH**; <kbd>Enter</kbd> plays it.

On Windows and Mac, the search page shows your last eight searches under the field: a click searches again, a right-click removes one, **Clear** removes them all. They stay on this computer. The iPhone keeps its own.

## Collections

On Windows and Mac, a film's or series' menu has **Add to collection…**: tick the collections it belongs to, or type a name to create a new one ("Friday nights", "To show Léa"). A collection can be renamed and deleted from its page; its titles stay in your library and no file moves. Home has a **Collections** row, on the iPhone too, and a collection you made a favorite shows in **Your favorites**.

You need Jellyfin's administrator account, or an account Jellyfin allows to manage collections.

> [!TIP]
> **Settings → Server → Library care → Movie collections** (administrator) asks Jellyfin to group the films of a same saga automatically, from TMDb.

### One card for a whole saga

The films of a collection can take a single place in the library: open the collection's menu and choose **Group in the library**. Its card opens a page with every title, in the order to watch them. **Stop grouping in the library** brings the separate posters back.

```figure shelf
A collection's own page: its name, its buttons, then its films in order.
1. **Watch** | The next film of the saga, named
2. The heart | The collection in **Your favorites**
3. **Watch order** or **Release date** | How the films are arranged
4. **UP NEXT** | Where you are in the saga
```

**Change the watch order…** lets you put the titles in your own order; **Back to release order** forgets it.

## A wrong poster or title

Jellyfin sometimes takes a film for another. In the title's menu, **Identify…** (administrator) searches again: pick the right one, and its poster, name and summary change. The titles Jellyfin did not recognise are listed in **Settings → Server → Library care → Titles to fix**.

## Remove a title from your disk

On the PC that runs Jellyfin, with the administrator account, the menu of a film, a show, a season or an episode has **Move to the Recycle Bin…**: its files go to Windows' Recycle Bin, never deleted for good, so you can bring them back. Mira refuses on a drive that has no Recycle Bin. **Show in File Explorer** opens the folder.

## Watch without a connection

On Windows and Mac, **Keep on this PC** (or **Keep on this Mac**) on a title's page downloads the original file from Jellyfin, with its subtitles, to watch it on a train or a plane. Kept titles are in **On this PC** in the left rail. Mira plays them before asking Jellyfin, and the next episode follows if you kept it too. Your Jellyfin account needs the right to download. {until 0.9.34}
On Windows and Mac, **Keep on this PC** (or **Keep on this Mac**) on a title's page (for a season, in the series' **⋮**) downloads the original file from Jellyfin, with its subtitles, to watch it on a train or a plane. Kept titles are in **On this PC** in the left rail. Mira plays them before asking Jellyfin, and the next episode follows if you kept it too. Your Jellyfin account needs the right to download. {since 0.9.34}

On iPhone, **Keep on this iPhone** does the same for a film or an episode. On mobile data, it waits for Wi-Fi, and it always leaves 1.5 GB free on the iPhone. Find what you kept in **Settings → On this iPhone**. Signing out removes it.

## Keyboard (Windows)

| Action | Keys |
| --- | --- |
| Search | <kbd>Ctrl</kbd> + <kbd>K</kbd> or <kbd>Ctrl</kbd> + <kbd>F</kbd> |
| Home, Movies, Shows, Whole library | <kbd>Ctrl</kbd> + <kbd>1</kbd> to <kbd>Ctrl</kbd> + <kbd>4</kbd> |
| From a poster to its neighbour | arrow keys |
| A poster's menu | <kbd>Shift</kbd> + <kbd>F10</kbd>, or right-click |
| Back | <kbd>Esc</kbd>, <kbd>Alt</kbd> + <kbd>←</kbd>, or the mouse's back button |
| Getting started guide | <kbd>F1</kbd> |
